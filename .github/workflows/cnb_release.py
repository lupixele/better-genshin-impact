#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""CNB Release Uploader  Dependencies: - requests -tqdm  Install dependencies: pip install requests tqdm"""

import os
import json
import requests
import time
import sys
import argparse
from typing import List, Dict, Optional
from pathlib import Path
from tqdm import tqdm


class CNBReleaseUploader:
    def __init__(self, token: str, base_url: str = "https://api.cnb.cool"):
        """Initialize CNB Release uploader          Args:             token: authentication token             base_url: API base URL"""
        self.token = token
        self.base_url = base_url
        self.headers = {
            'Accept': 'application/json',
            'Authorization': f'Bearer {token}',
            'Content-Type': 'application/json',
            'User-Agent': 'CNB-Release-Uploader/1.0.0',
            'Host': 'api.cnb.cool',
            'Connection': 'keep-alive'
        }

    def create_release(self, project_path: str, release_data: Dict) -> Optional[Dict]:
        """Create a new release          Args:             project_path: project path (for example: "bettergi/better-genshin-impact")             release_data: release data          Returns:             Created release information or None"""
        url = f"{self.base_url}/{project_path}/-/releases"

        # Print request information
        print("\\n📋 Request headers:")
        for key, value in self.headers.items():
            print(f"  {key}: {value}")

        try:
            response = requests.post(url, headers=self.headers, json=release_data)
            response.raise_for_status()

            release_info = response.json()
            print(f"✅ Release created successfully:{release_info.get('name', 'N/A')}")
            print(f"   Release ID: {release_info.get('id', 'N/A')}")
            print(f"   Tag Name: {release_info.get('tag_name', 'N/A')}")
            print(f"   Created At: {release_info.get('created_at', 'N/A')}")
            print(f"   Is Latest: {release_info.get('is_latest', False)}")
            return release_info

        except requests.exceptions.RequestException as e:
            print(f"❌ Failed to create release:{e}")
            if hasattr(e, 'response') and e.response is not None:
                print(f"Status code:{e.response.status_code}")
                print(f"Response content:{e.response.text}")
            return None

    def get_asset_upload_url(self, project_path: str, release_id: str, asset_name: str,
                             file_size: int, overwrite: bool = True) -> Optional[Dict]:
        """Get asset upload URL          Args:             project_path: project path             release_id: release ID             asset_name: asset name             file_size: file size             overwrite: whether to overwrite existing files          Returns:             A dictionary containing information such as upload_url or None"""
        url = f"{self.base_url}/{project_path}/-/releases/{release_id}/asset-upload-url"

        data = {
            "asset_name": asset_name,
            "overwrite": overwrite,
            "size": file_size
        }

        try:
            response = requests.post(url, headers=self.headers, json=data)
            response.raise_for_status()

            upload_info = response.json()
            print(f"✅ Obtain upload URL successfully")
            return upload_info

        except requests.exceptions.RequestException as e:
            print(f"❌ Failed to obtain upload URL ({asset_name}): {e}")
            if hasattr(e, 'response') and e.response is not None:
                print(f"Status code:{e.response.status_code}")
                print(f"Response content:{e.response.text}")
            return None

    def upload_asset(self, upload_url: str, file_path: str, show_progress: bool = True) -> bool:
        """Upload asset file          Args:             upload_url: upload URL             file_path: local file path             show_progress: whether to display the upload progress bar          Returns:             Is the upload successful?"""
        if not os.path.exists(file_path):
            print(f"❌ File does not exist:{file_path}")
            return False

        upload_headers = {
            'Accept': 'application/json',
            'Authorization': f'Bearer {self.token}',
        }

        file_size = os.path.getsize(file_path)
        file_name = os.path.basename(file_path)

        try:
            with open(file_path, 'rb') as file:
                if show_progress and file_size > 0:
                    # Create a progress bar
                    progress_bar = tqdm(
                        total=file_size,
                        unit='B',
                        unit_scale=True,
                        unit_divisor=1024,
                        desc=f"📤 Upload{file_name}",
                        ncols=80,
                        bar_format='{desc}: {percentage:3.0f}%|{bar}| {n_fmt}/{total_fmt} [{elapsed}<{remaining}, {rate_fmt}]'
                    )
                    
                    # Create a wrapper to update the progress bar
                    class ProgressFileWrapper:
                        def __init__(self, file_obj, progress_bar):
                            self.file_obj = file_obj
                            self.progress_bar = progress_bar
                            
                        def read(self, size=-1):
                            data = self.file_obj.read(size)
                            if data:
                                self.progress_bar.update(len(data))
                            return data
                            
                        def __getattr__(self, name):
                            return getattr(self.file_obj, name)
                    
                    wrapped_file = ProgressFileWrapper(file, progress_bar)
                    response = requests.put(upload_url, headers=upload_headers, data=wrapped_file)
                    progress_bar.close()
                else:
                    response = requests.put(upload_url, headers=upload_headers, data=file)
                    
                response.raise_for_status()

            print(f"📤 Upload to{upload_url}Return results:{response.status_code}")

            try:
                response_data = response.json()
                print(f"Response content (JSON):{json.dumps(response_data, indent=2, ensure_ascii=False)}")
            except (json.JSONDecodeError, ValueError):
                print(f"Response content (text):{response.text}")

            return True

        except requests.exceptions.RequestException as e:
            print(f"❌ File upload failed ({os.path.basename(file_path)}): {e}")
            if hasattr(e, 'response') and e.response is not None:
                print(f"Response status code:{e.response.status_code}")
                print(f"Response content:{e.response.text}")
            return False

    def verify_upload(self, verify_url: str) -> bool:
        """Verify upload is successful          Args:             verify_url: Verify URL          Returns:             Is the verification successful?"""
        try:
            response = requests.post(verify_url, headers=self.headers)
            response.raise_for_status()

            print(f"🔍 Verification request return status:{response.status_code}")

            try:
                response_data = response.json()
                print(f"Response content (JSON):{json.dumps(response_data, indent=2, ensure_ascii=False)}")
            except (json.JSONDecodeError, ValueError):
                print(f"Response content (text):{response.text}")

            return True

        except requests.exceptions.RequestException as e:
            print(f"❌ Verification upload failed:{e}")
            if hasattr(e, 'response') and e.response is not None:
                print(f"Verification status code:{e.response.status_code}")
                print(f"Verify response content:{e.response.text}")
            return False

    def upload_multiple_assets(self, project_path: str, release_id: str,
                               asset_files: List[str], overwrite: bool = True, show_progress: bool = True) -> List[bool]:
        """Upload multiple assets          Args:             project_path: project path             release_id: release ID             asset_files: asset file path list             overwrite: whether to overwrite existing files             show_progress: whether to display the progress bar          Returns:             List of upload results for each file"""
        results = []

        print(f"\\n📦 Start uploading{len(asset_files)}files to release{release_id}...")
        
        # Calculate total file size for overall progress display
        total_size = 0
        valid_files = []
        for file_path in asset_files:
            if os.path.exists(file_path):
                total_size += os.path.getsize(file_path)
                valid_files.append(file_path)
        
        if show_progress and valid_files:
            print(f"📊Total{len(valid_files)}valid files, total size:{total_size / 1024 / 1024:.2f} MB")
            print("" + "=" * 60)

        for i, file_path in enumerate(asset_files, 1):
            if not os.path.exists(file_path):
                print(f"❌ [{i}/{len(asset_files)}] Skip non-existent files:{file_path}")
                results.append(False)
                continue

            file_size = os.path.getsize(file_path)
            asset_name = os.path.basename(file_path)

            print(f"\n📁 [{i}/{len(asset_files)}] Process files:{asset_name}")
            print(f"File size:{file_size:,} bytes ({file_size / 1024 / 1024:.2f} MB)")

            # 1. Get the upload URL
            upload_info = self.get_asset_upload_url(
                project_path, release_id, asset_name, file_size, overwrite
            )

            if not upload_info:
                results.append(False)
                continue

            # 2. Upload files
            upload_success = self.upload_asset(upload_info['upload_url'], file_path, show_progress)
            time.sleep(1)

            # 3. Verify upload (if there is a verification URL)
            final_success = upload_success
            if upload_success and 'verify_url' in upload_info:
                verify_success = self.verify_upload(upload_info['verify_url'])
                final_success = verify_success
                if verify_success:
                    print(f"✅ Documents{asset_name}Uploaded and verified successfully")
                else:
                    print(f"❌ File{asset_name}Upload successful but verification failed")
            elif upload_success:
                print(f"✅ Documents{asset_name}Upload successful (no verification required)")

            results.append(final_success)

            # Avoid requesting too quickly
            if i < len(asset_files):
                time.sleep(1)

        return results


def load_config_from_json(json_input: str) -> Dict:
    """Load configuration from JSON string or file path      Args:         json_input: JSON string or JSON file path      Returns:         Configuration dictionary"""
    try:
        # First try parsing as a JSON string
        config = json.loads(json_input)
        print("✅ Loading configuration from JSON string successfully")
        return config
    except json.JSONDecodeError:
        # If that fails, try as file path
        try:
            if os.path.exists(json_input):
                with open(json_input, 'r', encoding='utf-8') as f:
                    config = json.load(f)
                print(f"✅ From file{json_input}Loading configuration successfully")
                return config
            else:
                raise FileNotFoundError(f"Configuration file does not exist:{json_input}")
        except Exception as e:
            raise ValueError(f"Unable to parse JSON configuration:{e}")


def validate_config(config: Dict) -> None:
    """Validate required fields of configuration      Args:         config: configuration dictionary      Raises:         ValueError: if the configuration is invalid"""
    required_fields = ['token', 'project_path', 'release_data']
    for field in required_fields:
        if field not in config:
            raise ValueError(f"Missing required field:{field}")

    # Verify release_data required fields
    release_required = ['tag_name', 'name']
    for field in release_required:
        if field not in config['release_data']:
            raise ValueError(f"release_data is missing a required field:{field}")

    # Verify asset_files
    if 'asset_files' in config and not isinstance(config['asset_files'], list):
        raise ValueError("asset_files must be an array")


def main():
    parser = argparse.ArgumentParser(description='CNB Release Uploader - JSON configuration version')
    parser.add_argument('config', help='JSON configuration string or JSON configuration file path')
    parser.add_argument('--dry-run', action='store_true', help='Only verify the configuration and do not perform uploading')
    parser.add_argument('--no-progress', action='store_true', help='Disable upload progress bar display')

    args = parser.parse_args()

    try:
        # Load configuration
        print("🔧 Load configuration...")
        config = load_config_from_json(args.config)

        # Verify configuration
        print("🔍 Verify configuration...")
        validate_config(config)

        # Print configuration information
        print("\\n📋 Configuration information:")
        print(f"   Token: {'*' * 20}")
        print(f"Project path:{config['project_path']}")
        print(f"Release name:{config['release_data']['name']}")
        print(f"Tag name:{config['release_data']['tag_name']}")
        print(f"Number of Asset files:{len(config.get('asset_files', []))}")

        if args.dry_run:
            print("\\n🧪 Dry-run mode, configuration verification passed, exit the program")
            return 0

        # Create an uploader instance
        uploader = CNBReleaseUploader(
            token=config['token'],
            base_url=config.get('base_url', 'https://api.cnb.cool')
        )

        # 1. Create release
        print("\\n🚀 Start creating release...")
        release_info = uploader.create_release(config['project_path'], config['release_data'])

        if not release_info:
            print("❌ Failed to create release, exit the program")
            return 1

        release_id = release_info.get('id')
        if not release_id:
            print("❌ Unable to obtain release ID, exit the program")
            return 1

        # 2. Upload assets (if any)
        asset_files = config.get('asset_files', [])
        if asset_files:
            overwrite = config.get('overwrite', True)
            show_progress = not args.no_progress  # A progress bar is shown by default unless --no-progress is specified
            results = uploader.upload_multiple_assets(
                config['project_path'], release_id, asset_files, overwrite, show_progress
            )

            # 3. Display results
            print("\n" + "=" * 50)
            print("📊 Summary of upload results:")
            print("=" * 50)

            success_count = sum(results)
            total_count = len(results)

            for i, (file_path, success) in enumerate(zip(asset_files, results)):
                status = "✅ Success" if success else "❌ failed"
                print(f"   [{i + 1}] {status} - {os.path.basename(file_path)}")

            print(f"\\n🎉 Complete! Uploaded successfully{success_count}/{total_count}files")

            if success_count == total_count:
                print("🎊 All files uploaded successfully!")
                return 0
            elif success_count > 0:
                print("⚠️ Some files were uploaded successfully, please check the failed files")
                return 2
            else:
                print("💥 All files failed to upload, please check configuration and network")
                return 1
        else:
            print("\\n📦 No asset file is specified, only release is created")
            return 0

    except Exception as e:
        print(f"❌ Program execution failed:{e}")
        return 1


if __name__ == "__main__":
    exit_code = main()
    sys.exit(exit_code)