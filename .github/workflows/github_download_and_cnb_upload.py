#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""GitHub Actions build download and upload scripts  This script is used for: 1. Download the latest builds (BetterGI_7z and BetterGI_Install) from GitHub Actions 2. Unzip the construct to your local computer 3. Call cnb_release.py to upload files to CNB  How to use:     python github_download_and_cnb_upload.py --cnb-token YOUR_CNB_TOKEN [--github-token YOUR_GITHUB_TOKEN] [--run-id RUN_ID]  Parameter description:     --cnb-token: CNB API Token (required)     --github-token: GitHub Personal Access Token (optional, used to increase API limits)     --run-id: Specify GitHub Actions run ID (optional, default to get the latest run)  Dependencies: - requests: HTTP request library - tqdm: progress bar display library  Install dependencies: pip install -r requirements.txt"""

import os
import sys
import json
import requests
import zipfile
import tempfile
import shutil
import re
from pathlib import Path
from typing import List, Dict, Optional
from tqdm import tqdm

# Import CNBReleaseUploader
from cnb_release import CNBReleaseUploader


class GitHubActionsDownloader:
    def __init__(self, token: Optional[str] = None):
        """Initialize the GitHub Actions downloader                  Args:             token: GitHub Personal Access Token (optional, used to increase API limits)"""
        self.token = token
        self.headers = {
            'Accept': 'application/vnd.github.v3+json',
            'User-Agent': 'BetterGI-Downloader/1.0.0'
        }
        if token:
            self.headers['Authorization'] = f'token {token}'
    
    def get_latest_workflow_run(self, owner: str, repo: str, workflow_file: str) -> Optional[Dict]:
        """Get the latest workflow run                  Args:             owner: warehouse owner             repo: warehouse name             workflow_file: workflow file name                      Returns:             Latest workflow run information or None"""
        url = f'https://api.github.com/repos/{owner}/{repo}/actions/workflows/{workflow_file}/runs'
        params = {
            'status': 'completed',
            'conclusion': 'success',
            'per_page': 1
        }
        
        try:
            response = requests.get(url, headers=self.headers, params=params)
            response.raise_for_status()
            
            data = response.json()
            runs = data.get('workflow_runs', [])
            
            if not runs:
                print("❌ No successfully completed workflow run found")
                return None
                
            latest_run = runs[0]
            print(f"✅ Find the latest workflow run:")
            print(f"   Run ID: {latest_run['id']}")
            print(f"Creation time:{latest_run['created_at']}")
            print(f"state:{latest_run['status']} / {latest_run['conclusion']}")
            print(f"Branch:{latest_run['head_branch']}")
            
            return latest_run
            
        except requests.exceptions.RequestException as e:
            print(f"❌ Failed to get workflow running:{e}")
            return None
    
    def get_artifacts(self, owner: str, repo: str, run_id: int) -> List[Dict]:
        """Get the list of constructs for a specified run                  Args:             owner: warehouse owner             repo: warehouse name             run_id: run ID                      Returns:             Construct List"""
        url = f'https://api.github.com/repos/{owner}/{repo}/actions/runs/{run_id}/artifacts'
        
        try:
            response = requests.get(url, headers=self.headers)
            response.raise_for_status()
            
            data = response.json()
            artifacts = data.get('artifacts', [])
            
            print(f"📦 found{len(artifacts)}constructs:")
            for artifact in artifacts:
                print(f"   - {artifact['name']} ({artifact['size_in_bytes']:,} bytes)")
            
            return artifacts
            
        except requests.exceptions.RequestException as e:
            print(f"❌ Failed to obtain the construct list:{e}")
            return []
    
    def download_artifact(self, owner: str, repo: str, artifact_id: int, 
                         artifact_name: str, download_dir: str) -> Optional[str]:
        """Download the specified construct                  Args:             owner: warehouse owner             repo: warehouse name             artifact_id: artifact ID             artifact_name: artifact name             download_dir: download directory                      Returns:             Downloaded file path or None"""
        url = f'https://api.github.com/repos/{owner}/{repo}/actions/artifacts/{artifact_id}/zip'
        
        try:
            print(f"📥 Start downloading the construct:{artifact_name}")
            response = requests.get(url, headers=self.headers, stream=True)
            response.raise_for_status()
            
            # Get total file size
            total_size = int(response.headers.get('content-length', 0))
            
            # Save to temporary file
            zip_path = os.path.join(download_dir, f"{artifact_name}.zip")
            
            # Create a progress bar using tqdm
            chunk_size = 8192
            with open(zip_path, 'wb') as f:
                with tqdm(
                    total=total_size,
                    unit='B',
                    unit_scale=True,
                    unit_divisor=1024,
                    desc=f"download{artifact_name}",
                    ncols=80,
                    bar_format='{desc}: {percentage:3.0f}%|{bar}| {n_fmt}/{total_fmt} [{elapsed}<{remaining}, {rate_fmt}]'
                ) as pbar:
                    for chunk in response.iter_content(chunk_size=chunk_size):
                        if chunk:
                            f.write(chunk)
                            pbar.update(len(chunk))
            
            print(f"✅ Download completed:{zip_path}")
            return zip_path
            
        except requests.exceptions.RequestException as e:
            print(f"❌ Failed to download construct ({artifact_name}): {e}")
            return None
    

    
    def extract_artifact(self, zip_path: str, extract_dir: str) -> List[str]:
        """Unzip the construct                  Args:             zip_path: ZIP file path             extract_dir: extract directory                      Returns:             Extracted file list"""
        extracted_files = []
        
        try:
            print(f"📂 Unzip the construct:{os.path.basename(zip_path)}")
            with zipfile.ZipFile(zip_path, 'r') as zip_ref:
                zip_ref.extractall(extract_dir)
                extracted_files = [os.path.join(extract_dir, name) for name in zip_ref.namelist()]
            
            print(f"✅ Decompression completed, total{len(extracted_files)}files")
            for file_path in extracted_files:
                if os.path.isfile(file_path):
                    size = os.path.getsize(file_path)
                    print(f"   - {os.path.basename(file_path)} ({size:,} bytes)")
            
            return extracted_files
            
        except Exception as e:
            print(f"❌ Decompression failed:{e}")
            return []


def extract_version_from_filename(filename: str) -> Optional[str]:
    """Extract version number from file name          Args:         filename: file name              Returns:         Version number or None"""
    # Remove extension
    import os
    filename_without_ext = os.path.splitext(filename)[0]
    
    # Match version number patterns, such as v1.2.3, 1.2.3-alpha.1, etc.
    patterns = [
        r'v?([0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?)',
        r'_v?([0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?)',
    ]
    
    for pattern in patterns:
        match = re.search(pattern, filename_without_ext)
        if match:
            return match.group(1)
    
    return None


def create_cnb_config(files: List[str], version: str, token: str) -> Dict:
    """Create CNB upload configuration          Args:         files: list of files to upload         version: version number         token: CNB token              Returns:         CNB configuration dictionary"""
    # Determine whether it is a pre-release version
    is_prerelease = '-' in version
    make_latest = "false" if is_prerelease else "true"
    
    config = {
        "token": token,
        "project_path": "bettergi/better-genshin-impact",
        "base_url": "https://api.cnb.cool",
        "overwrite": True,
        "release_data": {
            "tag_name": f"v{version}",
            "name": f"BetterGI v{version}",
            "body": f"BetterGI v{version}Automatic publishing",
            "draft": False,
            "prerelease": is_prerelease,
            "target_commitish": "main",
            "make_latest": make_latest
        },
        "asset_files": files
    }
    
    return config


def main():
    import argparse
    
    # Parse command line arguments
    parser = argparse.ArgumentParser(description='BetterGI construct download and upload tool')
    parser.add_argument('--run-id', type=str, help='Specifies the GitHub Actions run ID, if provided the latest run will not be fetched')
    parser.add_argument('--github-token', type=str, help='GitHub Personal Access Token')
    parser.add_argument('--cnb-token', type=str, required=True, help='CNB API Token (required)')
    args = parser.parse_args()
    
    print("🚀 BetterGI construct download and upload tool")
    print("=" * 50)
    
    # To obtain token, use command line parameters first, followed by environment variables.
    github_token = args.github_token or os.getenv('GITHUB_TOKEN')
    cnb_token = args.cnb_token or os.getenv('CNB_TOKEN')
    
    if not cnb_token:
        print("❌ Error: Please set CNB_TOKEN environment variable")
        return 1
    
    if not github_token:
        print("⚠️ WARNING: GITHUB_TOKEN is not set, API restrictions may be encountered")
    
    # Determine run ID
    if args.run_id:
        print(f"\\n🎯 Use specified run ID:{args.run_id}")
        run_id = args.run_id
    else:
        # Create a downloader to get the latest run ID
        downloader = GitHubActionsDownloader(github_token)
        print("\\n🔍 Find the latest workflow runs...")
        latest_run = downloader.get_latest_workflow_run('babalae', 'better-genshin-impact', 'publish.yml')
        if not latest_run:
            return 1
        run_id = str(latest_run['id'])
    
    # Use a fixed directory under the current directory and name it with the action run ID.
    work_dir = os.path.join(os.getcwd(), 'github_actions_cache', run_id)
    download_dir = os.path.join(work_dir, 'downloads')
    extract_dir = os.path.join(work_dir, 'extracted')
    
    print(f"\\n📁 Using working directory:{work_dir}")
    
    # Check if the unzipped file already exists
    all_files = []
    version = None
    
    # Check whether the decompression directory exists and contains files
    if os.path.exists(extract_dir):
        print("🔍 Check for existing constructs...")
        existing_files = []
        # expected construct name
        expected_artifacts = ['BetterGI_7z', 'BetterGI_Install']
        
        for artifact_name in expected_artifacts:
            artifact_extract_dir = os.path.join(extract_dir, artifact_name)
            if os.path.exists(artifact_extract_dir):
                for root, dirs, files in os.walk(artifact_extract_dir):
                    for file in files:
                        file_path = os.path.join(root, file)
                        existing_files.append(file_path)
                        
                        # Try to extract version number from filename
                        if not version:
                            filename = os.path.basename(file_path)
                            extracted_version = extract_version_from_filename(filename)
                            if extracted_version:
                                version = extracted_version
        
        if existing_files and version:
            print(f"✅ Found existing construct ({len(existing_files)}files), skip downloading")
            print(f"📋 Version number detected:{version}")
            all_files = existing_files
        else:
            print("⚠️ The directory already exists but no valid file was found, it will be downloaded again.")
    
    # If no existing file is found, download and decompress it
    if not all_files:
        print("📥 Need to download the construct, getting construct information...")
        
        # If the downloader has not been created yet, create it now
        if 'downloader' not in locals():
            downloader = GitHubActionsDownloader(github_token)
        
        # Get a list of constructs
        print("\\n📦 Get the list of constructs...")
        artifacts = downloader.get_artifacts('babalae', 'better-genshin-impact', int(run_id))
        if not artifacts:
            return 1
        
        # Screen the constructs you need
        target_artifacts = []
        for artifact in artifacts:
            if artifact['name'] in ['BetterGI_7z', 'BetterGI_Install']:
                target_artifacts.append(artifact)
        
        if len(target_artifacts) != 2:
            print(f"❌ Error: Expected to find 2 constructs, actually found{len(target_artifacts)}indivual")
            return 1
        
        print("📥Start downloading and unzipping the build...")
        os.makedirs(download_dir, exist_ok=True)
        os.makedirs(extract_dir, exist_ok=True)
        
        for artifact in target_artifacts:
            # download
            zip_path = downloader.download_artifact(
                'babalae', 'better-genshin-impact', 
                artifact['id'], artifact['name'], download_dir
            )
            
            if not zip_path:
                continue
            
            # Unzip
            artifact_extract_dir = os.path.join(extract_dir, artifact['name'])
            os.makedirs(artifact_extract_dir, exist_ok=True)
            
            extracted_files = downloader.extract_artifact(zip_path, artifact_extract_dir)
            
            # Collect files and extract version numbers
            for file_path in extracted_files:
                if os.path.isfile(file_path):
                    all_files.append(file_path)
                    
                    # Try to extract version number from filename
                    if not version:
                        filename = os.path.basename(file_path)
                        extracted_version = extract_version_from_filename(filename)
                        if extracted_version:
                            version = extracted_version
                            print(f"📋 Version number detected:{version}")
        
    if not all_files:
        print("❌ Error: No uploadable file found")
        return 1
    
    if not version:
        print("❌ Error: Unable to extract version number from file name")
        return 1
    
    print(f"\\n📋 Ready to upload{len(all_files)}files:")
    for file_path in all_files:
        size = os.path.getsize(file_path)
        print(f"   - {os.path.basename(file_path)} ({size:,} bytes)")
    
    # Create CNB configuration
    print("\\n⚙️ Create CNB configuration...")
    cnb_config = create_cnb_config(all_files, version, cnb_token)
    
    # Save configuration file
    config_path = os.path.join(work_dir, 'cnb_config.json')
    with open(config_path, 'w', encoding='utf-8') as f:
        json.dump(cnb_config, f, indent=2, ensure_ascii=False)
    
    print(f"✅ Profile saved:{config_path}")
    
    # Call CNBReleaseUploader directly
    print("\\n🚀 Start uploading to CNB...")
    
    try:
        # Create CNBReleaseUploader instance
        uploader = CNBReleaseUploader(
            token=cnb_config['token'],
            base_url=cnb_config.get('base_url', 'https://api.cnb.cool')
        )
        
        # create release
        print(f"📝 Create release:{cnb_config['release_data']['name']}")
        release_result = uploader.create_release(
            project_path=cnb_config['project_path'],
            release_data=cnb_config['release_data']
        )
        
        if not release_result:
            print("❌ Failed to create release")
            return 1
        
        print(f"✅ Release created successfully:{release_result['name']}")
        
        # Upload files
        print(f"📤 Start uploading{len(cnb_config['asset_files'])}files...")
        upload_results = uploader.upload_multiple_assets(
            project_path=cnb_config['project_path'],
            release_id=release_result['id'],
            asset_files=cnb_config['asset_files'],
            overwrite=cnb_config.get('overwrite', True)
        )
        
        # Check upload results
        success_count = sum(1 for result in upload_results if result)
        total_count = len(upload_results)
        
        print(f"\\n📊 Summary of upload results:")
        print(f"✅ Success:{success_count}/{total_count}")
        
        if success_count < total_count:
            print(f"❌ Failure:{total_count - success_count}/{total_count}")
            for i, result in enumerate(upload_results):
                if not result:
                    file_name = os.path.basename(cnb_config['asset_files'][i])
                    print(f"      - {file_name}: Upload failed")
        
        if success_count == total_count:
            print("\\n🎉 All files uploaded!")
            return 0
        else:
            print("\\n❌ Some files failed to upload")
            return 1
            
    except Exception as e:
        print(f"❌ CNB upload failed:{e}")
        return 1


if __name__ == '__main__':
    try:
        exit_code = main()
        sys.exit(exit_code)
    except KeyboardInterrupt:
        print("\\n⚠️ User interrupts operation")
        sys.exit(1)
    except Exception as e:
        print(f"\\n💥 Program exception:{e}")
        sys.exit(1)